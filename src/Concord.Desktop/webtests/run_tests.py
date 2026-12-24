"""Web A's page tests: loads web/index.html from disk once per suite in headless Edge (fake adapter, ?test=<suite>) and
reads the results tests.js writes into the page. usage: python -I run_tests.py [suite ...]
CONCORD_CHROME = the path of another Chromium browser, when headless Edge prints nothing.
Edge runs with a throwaway profile folder; only the process this script started is waited on (never killed by name).
Exit code 0 = every test passed."""
import html
import json
import os
import re
import subprocess
import sys
import tempfile
import urllib.parse

EDGE = os.environ.get("CONCORD_CHROME") or r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"
HERE = os.path.dirname(os.path.abspath(__file__))
PAGE = "file:///" + os.path.join(HERE, "..", "web", "index.html").replace("\\", "/")
SUITES = {
    "unit": "scenario=normal&speed=20",
    "normal": "scenario=normal&speed=20",
    "clean": "scenario=normal&speed=20&set=resaver:C:\\Users\\you\\Tools\\ReSaver++",
    "empty": "scenario=empty&speed=20",
    "error": "scenario=error&speed=20",
    "greyed": "scenario=greyed&speed=20",
    "fixes": "scenario=normal&speed=20",
    "fold": "scenario=normal&speed=20",
    "fix2": "scenario=normal&speed=20",
    "one": "scenario=normal&speed=20",
    "upd": "scenario=normal&speed=20",
    "tooldrop": "scenario=normal&speed=20",
    "tool3": "scenario=normal&speed=20",
    "tools020": "scenario=normal&speed=20",
    "first021": "scenario=normal&speed=20",
    "progress": "scenario=normal&speed=20",
    "fixit021": "scenario=normal&speed=20",
    "clicks": "scenario=normal&speed=20",
    "real022": "scenario=normal&speed=20",
    "own": "scenario=normal&speed=20",
    "own-blocked": "scenario=normal&speed=20&own=blocked",
    "own-refused": "scenario=normal&speed=20&own=refused",
    "own-busy": "scenario=normal&speed=20&own=busy",
    "own-partly": "scenario=normal&speed=20&own=partly",
    "own-known": "scenario=normal&speed=20&known=1",
    "nohc022": "scenario=normal&speed=20",
    "nohcoff022": "scenario=normal&speed=20",
    "firstuse": "scenario=normal&speed=20",
    "small": "scenario=normal&speed=20&set=resaver:C:\\Users\\you\\Tools\\ReSaver++",
    "laptop": "scenario=normal&speed=20&set=resaver:C:\\Users\\you\\Tools\\ReSaver++",
}
# milliseconds of page time a suite may take (the others: 30000)
BUDGET = {"tool3": 90000, "clicks": 900000, "small": 900000, "laptop": 900000}
# the window of a suite (the others: 1400,1000): a page of 900x560 (the smallest window) and of 1280x650 (a 1080p
# screen at 150 percent); a headless window has 22 and 98 more
SIZE = {"small": "922,658", "laptop": "1302,748", "real022": "1302,1000"}


def run(suite, prof):
    url = PAGE + "?" + urllib.parse.quote(SUITES[suite] + "&test=" + suite, safe="=&:\\") + "#home"
    p = subprocess.run([EDGE, "--headless=new", "--disable-gpu", f"--user-data-dir={prof}", "--allow-file-access-from-files",
                        "--window-size=" + SIZE.get(suite, "1400,1000"), f"--virtual-time-budget={BUDGET.get(suite, 30000)}", "--dump-dom", url],
                       capture_output=True, text=True, encoding="utf-8", timeout=600)
    m = re.search(r'<pre id="test-results">(.*?)</pre>', p.stdout, re.S)
    if not m:
        return {"suite": suite, "pass": 0, "fail": 1, "results": [{"test": "page", "ok": False, "what": "no results (the page did not finish)"}]}
    return json.loads(html.unescape(m.group(1)))


def main():
    names = sys.argv[1:] or list(SUITES)
    prof = tempfile.mkdtemp(prefix="edgea_")
    total_fail = 0
    for s in names:
        r = run(s, prof)
        total_fail += r["fail"]
        print(f"{s}: {r['pass']} passed, {r['fail']} failed")
        for x in r["results"]:
            if not x["ok"]:
                print(f"  FAIL [{x['test']}] {x['what']}")
    print("ALL PASSED" if total_fail == 0 else f"{total_fail} FAILED")
    return 0 if total_fail == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
