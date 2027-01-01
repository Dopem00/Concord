# Part of Concord. Ported from SkySteward by A Piranha (Piranha91), https://github.com/Piranha91/SkySteward,
# tests/python/test_records.py at commit c27cf8c4, with the author's permission. Co-authored by A Piranha.
# Copyright (C) 2026 A Piranha; changes Copyright (C) 2026 Dopem.
# Licensed under the GNU General Public License version 3 only (GPL-3.0-only); see LICENSE.
# Changes from the original: engine path.
"""Instance record formats: what the checker accepts, and the honesty rules it refuses on.

Every record here is synthetic. Real records belong to the instance they describe and are never in this repository.
"""
import json
from pathlib import Path
import sys
import tempfile
import unittest

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent / "concord" / "concord_capture" / "engine"   # Concord: the vendored engine
sys.path.insert(0, str(ROOT))
sys.path.insert(0, str(HERE))
from skysteward import records as R
from fixtures import run, write_json

SCRIPT = ROOT / "skysteward" / "records.py"
FILE = {"path": "evidence/report-9001.json", "sha256": "a" * 64}
PAGE = {"url": "https://example.invalid/pages/9001", "readDate": "2026-11-30"}


def doc(kind, **body):
    return {"schemaVersion": 1, "kind": kind, **body}


class RecordTests(unittest.TestCase):
    def problems(self, d, containing=None):
        found = R.check(d)
        if containing is not None:
            self.assertTrue(any(containing in s for s in found), f"expected a problem containing {containing!r} in {found}")
        return found

    def test_every_empty_template_holds(self):
        for kind in R.KINDS:
            self.assertEqual([], R.check(R.template(kind)), kind)

    def test_unknown_kind_and_schema_are_refused(self):
        self.problems({"schemaVersion": 2, "kind": "decisions", "decisions": []}, "schemaVersion is 1")
        self.problems(doc("shopping-list"), "kind is one of")
        self.problems([], "JSON object")

    def test_installer_choices_keep_ground_truth_and_inference_apart(self):
        option = {"step": "Patches", "group": "Compatibility", "option": "Alpha patch"}
        good = doc("installer-choices", mods={
            "Hub": {"provenance": "recorded-at-install", "selected": [option], "unselected": []},
            "Guess": {"provenance": "archive-diff", "selected": [option], "archive": {"file": "hub.7z", "sha256": None},
                      "ambiguity": "two options install identical files and cannot be told apart"},
            "Nothing known": {"provenance": "unknown"}})
        self.assertEqual([], R.check(good))
        good["mods"]["Guess"].pop("ambiguity")
        self.problems(good, "could not be told apart")
        good["mods"]["Guess"]["ambiguity"] = None
        good["mods"]["Guess"].pop("archive")
        self.problems(good, "names that archive")
        self.problems(doc("installer-choices", mods={"X": {"provenance": "ric", "selected": []}}), "provenance is one of")
        self.problems(doc("installer-choices", mods={"X": {"provenance": "unknown", "selected": [option]}}), "unknown provenance")
        self.problems(doc("installer-choices", mods={"X": {"provenance": "user-stated", "selected": [{"option": "o"}]}}), "step, group and option")

    def test_an_installer_may_leave_a_step_or_group_unnamed_but_never_an_option(self):
        def record(option):
            return doc("installer-choices", mods={"X": {"provenance": "recorded-at-install", "selected": [option]}})
        self.assertEqual([], R.check(record({"step": "", "group": "", "option": "Alpha patch"})))
        self.assertEqual([], R.check(record({"step": " ", "group": "Compatibility", "option": "Alpha patch"})))
        self.problems(record({"step": "Patches", "group": "Compatibility", "option": ""}), "step, group and option")
        self.problems(record({"step": None, "group": "Compatibility", "option": "Alpha patch"}), "never a missing field")

    def test_an_installation_says_what_was_checked_or_that_nothing_was(self):
        row = {"mod": "Hub", "date": "2026-11-24", "by": "assistant", "nexusId": 9001,
               "archive": {"file": "hub-1-0.7z", "sha256": "b" * 64},
               "verification": [{"check": "installed files compared with the archive by hash", "result": "1,361 of 1,361 identical"}],
               "notTested": ["not tested in game"]}
        self.assertEqual([], R.check(doc("installations", installations=[row])))
        self.problems(doc("installations", installations=[dict(row, verification=[])]), "was not verified")
        self.assertEqual([], R.check(doc("installations", installations=[dict(row, verification=[], unverified="Nothing was checked after install.")])))
        self.problems(doc("installations", installations=[dict(row, by="someone")]), "who installed it")
        self.problems(doc("installations", installations=[dict(row, nexusId=0)]), "nexusId")
        self.problems(doc("installations", installations=[dict(row, archive={"file": "x.7z", "sha256": "short"})]), "archive sha256")

    def test_a_decision_keeps_its_basis_and_needs_evidence_where_it_claims_a_source(self):
        advice = {"id": "d1", "date": "2026-11-30", "subject": "Alpha.esp + Beta.esp", "decision": "load Alpha after Beta",
                  "reason": "the author's page says so", "basis": "author-advice", "status": "active", "evidence": [FILE]}
        taste = {"id": "d2", "date": "2026-11-30", "subject": "Gamma", "decision": "disabled", "reason": "does not fit the list",
                 "basis": "user-preference", "status": "active", "statedBy": "the user, 2026-11-30"}
        self.assertEqual([], R.check(doc("decisions", decisions=[advice, taste])))
        self.problems(doc("decisions", decisions=[dict(advice, evidence=[])]), "evidence list")
        self.problems(doc("decisions", decisions=[dict(advice, basis="because")]), "basis is one of")
        self.problems(doc("decisions", decisions=[dict(taste, statedBy="")]), "whose")
        self.problems(doc("decisions", decisions=[advice, dict(advice)]), "repeats an id")
        self.problems(doc("decisions", decisions=[dict(advice, evidence=[{"path": "x"}])]), "sha256")
        self.problems(doc("decisions", decisions=[dict(advice, evidence=[{"url": "https://example.invalid"}])]), "readDate")

    def test_a_changed_decision_supersedes_and_never_rewrites(self):
        old = {"id": "d1", "date": "2026-11-01", "subject": "Gamma", "decision": "enabled", "reason": "trial", "basis": "assistant-judgement", "status": "active"}
        new = dict(old, id="d2", date="2026-11-30", decision="disabled", reason="trial ended", supersedes="d1")
        self.problems(doc("decisions", decisions=[old, new]), "marked superseded or reversed")
        self.assertEqual([], R.check(doc("decisions", decisions=[dict(old, status="superseded"), new])))
        self.problems(doc("decisions", decisions=[dict(new, supersedes="nope")]), "must exist")

    def test_a_patch_candidate_is_not_verified_without_a_named_check(self):
        search = {"kind": "nexus-catalogue", "date": "2026-11-30", "unreadSources": 0, "evidence": [FILE]}
        cand = {"file": "Alpha - Beta Patch.esp", "status": "candidate"}
        pair = {"pair": ["Alpha.esp", "Beta.esp"], "searches": [search], "candidates": [cand]}
        self.assertEqual([], R.check(doc("patch-candidates", pairs=[pair])))
        verified = dict(cand, status="verified")
        self.problems(doc("patch-candidates", pairs=[dict(pair, candidates=[verified])]), "what check decided that")
        verified["verification"] = {"by": "SkyWright patchprobe --verify", "what": "its records cover the conflicting records",
                                    "date": "2026-12-01", "evidence": [FILE]}
        self.assertEqual([], R.check(doc("patch-candidates", pairs=[dict(pair, candidates=[verified])])))
        self.problems(doc("patch-candidates", pairs=[dict(pair, candidates=[dict(cand, verification={"by": "x"})])]), "carries no verification")
        self.problems(doc("patch-candidates", pairs=[dict(pair, candidates=[dict(cand, status="fixes it")])]), "its status")

    def test_absence_cannot_be_claimed_over_unread_sources(self):
        unread = {"kind": "nexus-catalogue", "date": "2026-11-30", "unreadSources": 3, "evidence": [FILE]}
        pair = {"pair": ["Alpha.esp", "Beta.esp"], "searches": [unread], "candidates": []}
        self.problems(doc("patch-candidates", pairs=[pair]), "whether absence may be claimed")
        pair["absence"] = {"claimable": True, "why": "nothing was found"}
        self.problems(doc("patch-candidates", pairs=[pair]), "did not read every source")
        pair["absence"] = {"claimable": False, "why": "three archive listings were not read"}
        self.assertEqual([], R.check(doc("patch-candidates", pairs=[pair])))
        self.problems(doc("patch-candidates", pairs=[dict(pair, searches=[])]), "searches it rests on")

    def test_pending_items_leave_only_when_done_or_dropped(self):
        item = {"id": "p1", "what": "check the texture mods for newer releases", "opened": "2026-11-01", "status": "open", "next": "one version-check pass"}
        self.assertEqual([], R.check(doc("pending", items=[item])))
        self.problems(doc("pending", items=[dict(item, next="")]), "next action")
        self.problems(doc("pending", items=[dict(item, status="done")]), "the outcome")
        self.assertEqual([], R.check(doc("pending", items=[dict(item, status="dropped", closed="2026-11-30", outcome="no longer wanted")])))

    def test_vetting_names_unread_sources_and_unassessed_checks(self):
        row = {"name": "Alpha", "date": "2026-11-30",
               "sources": [{"what": "the mod's Nexus page", "reading": "read", "evidence": [PAGE]},
                           {"what": "a patch hub's page", "reading": "unavailable", "reason": "the page could not be fetched"}],
               "checks": [{"question": "does it need a patch for Beta?", "state": "assessed", "finding": "the author says yes"},
                          {"question": "does it edit cells?", "state": "unassessed", "reason": "no record inspection was run"}],
               "verdict": None}
        self.assertEqual([], R.check(doc("vetting", mods=[row])))
        self.problems(doc("vetting", mods=[dict(row, sources=[{"what": "a page", "reading": "not-read"}])]), "says why")
        self.problems(doc("vetting", mods=[dict(row, sources=[{"what": "a page", "reading": "read"}])]), "evidence list")
        self.problems(doc("vetting", mods=[dict(row, checks=[{"question": "q", "state": "unassessed"}])]), "the reason when unassessed")
        self.problems(doc("vetting", mods=[dict(row, checks=[])]), "what was checked")
        self.problems(doc("vetting", mods=[dict(row, verdict={"decision": "install"})]), "who decided")

    def test_cli_checks_without_rewriting_and_never_overwrites(self):
        scratch = tempfile.TemporaryDirectory(prefix="ss-records-")
        self.addCleanup(scratch.cleanup)
        root = Path(scratch.name)
        new = root / "decisions.json"
        done = run([sys.executable, "-E", "-s", SCRIPT, "new", "decisions", "--out", new])
        self.assertEqual(0, done.returncode, done.stderr)
        before = new.read_bytes()
        done = run([sys.executable, "-E", "-s", SCRIPT, "new", "decisions", "--out", new])
        self.assertEqual(2, done.returncode)
        self.assertEqual(before, new.read_bytes())
        bad = write_json(root / "bad.json", doc("decisions", decisions=[{"id": "d1"}]))
        garbage = root / "garbage.json"
        garbage.write_text("{ not json")
        done = run([sys.executable, "-E", "-s", SCRIPT, "check", new, bad, garbage])
        self.assertEqual(2, done.returncode)
        self.assertIn("decisions.json: holds.", done.stdout)
        self.assertIn("bad.json", done.stderr)
        self.assertIn("could not be read as JSON", done.stderr)
        self.assertEqual(before, new.read_bytes())


if __name__ == "__main__":
    unittest.main()
