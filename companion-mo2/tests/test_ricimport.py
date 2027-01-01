# Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
# tests/python/test_ricimport.py at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
# Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
# Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
# Changes from the original: engine path.
# Reads the save format of Remember Installation Choices by miere
# (https://www.nexusmods.com/skyrimspecialedition/mods/140678); no RIC code is included.
"""RIC interoperability and lossless merges, using synthetic saves only (no MO2 or RIC import)."""
import copy
import hashlib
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
from skysteward import records, ricimport as R
from fixtures import run, write_json

SCRIPT = ROOT / "skysteward" / "ricimport.py"


def save_data():
    # Repeated labels and empty headings are legitimate installer UI, not missing data.
    return {"steps": [{"title": "", "widgetIndex": 2, "groups": [
        {"title": "", "widgetIndex": 1, "choices": [
            {"text": "Café option", "widgetIndex": 4, "isChecked": True},
            {"text": "Café option", "widgetIndex": 5, "isChecked": False}]}]}]}


class RicImportTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory(prefix="ric-test-")
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.instance = self.root / "instance"
        self.mods = self.instance / "mods"
        self.saves = self.root / "plugin-data" / "saves_v4" / "Synthetic_Game"
        self.mods.mkdir(parents=True)
        self.saves.mkdir(parents=True)
        (self.instance / "ModOrganizer.ini").write_text("[General]\n", encoding="utf-8")
        self.out = self.root / "records" / "choices.json"
        self.mod("Patch Hub")
        self.save = write_json(self.saves / "Patch Hub.json", save_data())

    def mod(self, name, meta=True):
        folder = self.mods / name
        folder.mkdir()
        if meta:
            (folder / "meta.ini").write_text("[General]\nversion=2.0\ninstallationFile=hub.7z\n", encoding="utf-8")
        return folder

    def build(self, **kw):
        return R.build(self.instance, self.mods, self.saves, **kw)

    def cli(self, *extra, out=None):
        return run([sys.executable, "-E", "-s", SCRIPT, "--instance", self.instance,
                    "--mods-dir", self.mods, "--ric-dir", self.saves, "--out", out or self.out, *extra], cwd=self.root)

    def refused(self, *args, containing):
        result = self.cli(*args)
        self.assertEqual(2, result.returncode, result.stdout + result.stderr)
        self.assertIn(containing, result.stderr)
        self.assertNotIn("Traceback", result.stderr)
        self.assertEqual(1, len(result.stderr.strip().splitlines()))
        self.assertFalse(self.out.exists())

    def test_cli_imports_choices_with_identity_positions_and_provenance(self):
        before = self.save.read_bytes()
        result = self.cli()
        self.assertEqual(0, result.returncode, result.stderr)
        doc = json.loads(self.out.read_text(encoding="utf-8"))
        self.assertEqual([], records.check(doc))
        self.assertEqual(str(self.instance), doc["instance"])
        mod = doc["mods"]["Patch Hub"]
        self.assertEqual("recorded-at-install", mod["provenance"])
        self.assertEqual([{"step": "", "group": "", "option": "Café option", "ricPosition": [0, 0, 0],
                           "ricWidgetIndices": [2, 1, 4]}], mod["selected"])
        self.assertEqual([0, 0, 1], mod["unselected"][0]["ricPosition"])
        self.assertEqual([2, 1, 5], mod["unselected"][0]["ricWidgetIndices"])
        self.assertEqual(hashlib.sha256(before).hexdigest(), mod["ricSource"]["sha256"])
        self.assertEqual(str(self.save), mod["ricSource"]["path"])
        self.assertEqual("unverified", mod["installationMatch"]["status"])
        self.assertNotIn("archive", mod)  # Current meta.ini cannot identify the RIC capture's archive.
        self.assertEqual("caller-supplied", doc["ricImport"]["directoryAssociation"])
        self.assertEqual(before, self.save.read_bytes())
        checked = run([sys.executable, "-E", "-s", ROOT / "skysteward" / "records.py", "check", self.out])
        self.assertEqual(0, checked.returncode, checked.stderr)

    def test_older_saves_without_widget_indices_keep_unknown_indices(self):
        data = save_data()
        step = data["steps"][0]
        group = step["groups"][0]
        for item in [step, group, *group["choices"]]:
            del item["widgetIndex"]
        write_json(self.save, data)
        self.assertEqual([-1, -1, -1], self.build()["mods"]["Patch Hub"]["selected"][0]["ricWidgetIndices"])

    def test_utf8_bom_and_unicode_mod_names(self):
        self.mod("Éclat & snow")
        path = self.saves / "Éclat & snow.json"
        path.write_text(json.dumps(save_data(), ensure_ascii=False), encoding="utf-8-sig")
        self.assertIn("Éclat & snow", self.build()["mods"])

    def test_v3_escaped_filenames_match_only_with_explicit_layout(self):
        self.save.rename(self.saves / "Patch_Hub.json")
        self.refused(containing="no RIC save matched")
        self.assertEqual("v3", self.build(layout="v3")["mods"]["Patch Hub"]["ricSource"]["layout"])

    def test_v3_filename_collisions_refuse_instead_of_guessing(self):
        self.save.rename(self.saves / "Patch_Hub.json")
        self.mod("Patch_Hub")
        self.refused("--layout", "v3", containing="matches several mod folders")

    def test_coverage_includes_disabled_mods_and_unmatched_saves(self):
        self.mod("Disabled Hub", meta=False)
        write_json(self.saves / "Disabled Hub.json", save_data())
        self.mod("No save")
        (self.saves / "Removed mod.json").write_text("not inspected because unmatched", encoding="utf-8")
        doc = self.build()
        self.assertIn("Disabled Hub", doc["mods"])  # No active profile is required.
        self.assertIsNone(doc["mods"]["Disabled Hub"]["installationMatch"]["metadataAtImport"])
        self.assertEqual("No save", doc["ricImport"]["modsWithoutSave"][0]["mod"])
        self.assertEqual("Removed mod.json", doc["ricImport"]["unmatchedSaves"][0]["file"])
        self.assertNotIn("No save", doc["mods"])
        self.assertIn("unvisited", doc["ricImport"]["coverage"])

    def test_all_unchecked_is_a_record_not_an_empty_or_failed_install(self):
        data = save_data()
        data["steps"][0]["groups"][0]["choices"][0]["isChecked"] = False
        write_json(self.save, data)
        mod = self.build()["mods"]["Patch Hub"]
        self.assertEqual([], mod["selected"])
        self.assertEqual(2, len(mod["unselected"]))

    def test_merge_preserves_legacy_records_and_annotations(self):
        old = records.template("installer-choices")
        old["source_instance"] = "Prior list"
        old["mods"]["Other mod"] = {"provenance": "user-stated", "selected": [], "notes": "keep this"}
        path = write_json(self.root / "old.json", old)
        before = path.read_bytes()
        merged = self.build(merge=path)
        self.assertEqual(old["mods"]["Other mod"], merged["mods"]["Other mod"])
        self.assertEqual("Prior list", merged["source_instance"])
        self.assertEqual(hashlib.sha256(before).hexdigest(), merged["ricImport"]["mergeSource"]["sha256"])
        self.assertEqual(before, path.read_bytes())

    def test_repeat_import_preserves_unchanged_row_and_added_notes(self):
        old = self.build()
        old["mods"]["Patch Hub"]["notes"] = "Reviewed for later discussion"
        path = write_json(self.root / "old.json", old)
        doc = self.build(merge=path)
        self.assertEqual(old["mods"], doc["mods"])
        self.assertEqual([], doc["ricImport"]["importedMods"])
        self.assertEqual(["Patch Hub"], doc["ricImport"]["unchangedMods"])

    def test_conflicting_merge_refuses_until_explicit_replacement(self):
        old = records.template("installer-choices")
        old["mods"]["patch hub"] = {"provenance": "user-stated", "selected": [], "notes": "earlier choices"}
        path = write_json(self.root / "old.json", old)
        before = path.read_bytes()
        self.refused("--merge", path, containing="already has a different record")
        result = self.cli("--merge", path, "--replace", "Patch Hub")
        self.assertEqual(0, result.returncode, result.stderr)
        doc = json.loads(self.out.read_text(encoding="utf-8"))
        self.assertEqual(["patch hub"], doc["ricImport"]["replacedMods"])
        self.assertEqual(["Patch Hub"], list(doc["mods"]))
        self.assertEqual(before, path.read_bytes())

    def test_new_capture_or_changed_mod_metadata_requires_review(self):
        old = write_json(self.root / "old.json", self.build())
        for target, replacement in ((self.save, json.dumps({"steps": [*save_data()["steps"], *save_data()["steps"]]})),
                                    (self.mods / "Patch Hub" / "meta.ini", "[General]\nversion=3.0\n")):
            with self.subTest(file=target.name):
                before = target.read_bytes()
                original_stat = target.stat()
                target.write_text(replacement, encoding="utf-8")
                self.refused("--merge", old, containing="already has a different record")
                target.write_bytes(before)
                os.utime(target, ns=(original_stat.st_atime_ns, original_stat.st_mtime_ns))

    def test_bad_saves_never_leave_partial_output(self):
        self.mod("Z broken")  # Sorted after the valid save, testing all-or-nothing import.
        broken = self.saves / "Z broken.json"
        cases = ['{"steps":[],"steps":[]}', "not json", "[]", '{"steps": []}', '{"steps": {}}']
        for value in (None, "false", 0, {}, []):
            data = save_data()
            data["steps"][0]["groups"][0]["choices"][0]["isChecked"] = value
            cases.append(json.dumps(data))
        data = save_data()
        del data["steps"][0]["groups"][0]["choices"][0]["isChecked"]
        cases.append(json.dumps(data))
        data = save_data()
        data["steps"][0]["widgetIndex"] = True
        cases.append(json.dumps(data))
        for raw in cases:
            with self.subTest(raw=raw):
                broken.write_text(raw, encoding="utf-8")
                self.refused(containing="Z broken.json")

    def test_empty_or_unmatched_directory_refuses(self):
        self.save.unlink()
        self.refused(containing="contains no JSON files")
        write_json(self.saves / "Removed.json", save_data())
        self.refused(containing="no RIC save matched")

    def test_wrong_instance_or_malformed_merge_refuses(self):
        old = records.template("installer-choices")
        old["instance"] = str(self.root / "other-instance")
        path = write_json(self.root / "old.json", old)
        self.refused("--merge", path, containing="different instance")
        old.pop("instance")
        old["mods"] = {"Malformed": {"provenance": [], "selected": []}}
        write_json(path, old)
        self.refused("--merge", path, containing="fails the record checker")

    def test_ambiguous_existing_names_refuse(self):
        old = records.template("installer-choices")
        old["mods"] = {name: {"provenance": "unknown"} for name in ("Patch Hub", "patch hub")}
        path = write_json(self.root / "old.json", old)
        self.refused("--merge", path, containing="ambiguous names")

    def test_replace_must_name_an_existing_and_matched_mod(self):
        self.refused("--replace", "Patch Hub", containing="not in the existing record")
        old = records.template("installer-choices")
        old["mods"]["Absent"] = {"provenance": "unknown"}
        path = write_json(self.root / "old.json", old)
        self.refused("--merge", path, "--replace", "Absent", containing="no matching RIC save")

    def test_refuses_missing_instance_or_directories(self):
        (self.instance / "ModOrganizer.ini").unlink()
        self.refused(containing="has no ModOrganizer.ini")
        (self.instance / "ModOrganizer.ini").touch()
        result = self.cli("--mods-dir", self.root / "missing")
        self.assertEqual(2, result.returncode)
        self.assertIn("mods folder is unavailable", result.stderr)

    def test_output_cannot_overwrite_or_live_in_input_folders(self):
        write_json(self.out, {"keep": True})
        before = self.out.read_bytes()
        result = self.cli()
        self.assertEqual(2, result.returncode)
        self.assertEqual(before, self.out.read_bytes())
        for output in (self.mods / "out.json", self.saves / "out.json", self.root / "out.txt"):
            with self.subTest(output=output):
                result = self.cli(out=output)
                self.assertEqual(2, result.returncode, result.stderr)
                self.assertFalse(output.exists())

    def test_publish_race_does_not_truncate_destination_or_leave_temp(self):
        write_json(self.out, {"keep": True})
        before = self.out.read_bytes()
        with self.assertRaises(FileExistsError):
            R.write_new(self.out, self.build())
        self.assertEqual(before, self.out.read_bytes())
        self.assertEqual([self.out], list(self.out.parent.iterdir()))

    def test_changed_save_during_import_refuses(self):
        original = R.choices

        def concurrent_capture(doc):
            value = original(doc)
            self.save.write_text("{}", encoding="utf-8")
            return value

        with patch.object(R, "choices", side_effect=concurrent_capture):
            with self.assertRaisesRegex(R.Refusal, "changed during import"):
                self.build()

    def test_checker_rejects_false_freshness_missing_provenance_and_duplicate_positions(self):
        good = self.build()
        mutations = [
            (lambda d: d["mods"]["Patch Hub"]["installationMatch"].update(status="verified"), "unverified"),
            (lambda d: d["mods"]["Patch Hub"].update(provenance="archive-diff"), "recorded-at-install"),
            (lambda d: d["mods"]["Patch Hub"]["ricSource"].update(sha256="bad"), "sha256"),
            (lambda d: d["mods"]["Patch Hub"]["unselected"][0].update(ricPosition=[0, 0, 0]), "repeats"),
            (lambda d: d["mods"]["Patch Hub"]["selected"][0].update(ricWidgetIndices=[0, False, 1]), "indices"),
            (lambda d: d["ricImport"].update(modsWithoutSave=[{"mod": "Unknown"}]), "reason"),
            (lambda d: d["ricImport"].update(directoryAssociation="verified"), "caller-supplied"),
            (lambda d: d["mods"]["Patch Hub"].pop("installationMatch"), "installationMatch"),
        ]
        for mutate, problem in mutations:
            with self.subTest(problem=problem):
                doc = copy.deepcopy(good)
                mutate(doc)
                self.assertTrue(any(problem in p for p in records.check(doc)))


if __name__ == "__main__":
    unittest.main()
