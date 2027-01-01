"""Web A's page tests: loads web/index.html from disk once per suite in headless Edge (fake adapter, ?test=<suite>) and
reads the results tests.js writes into the page. usage: python -I run_tests.py [suite ...]
CONCORD_CHROME = the path of another Chromium browser, when headless Edge prints nothing.
Edge runs with a throwaway profile folder; only the process this script started is waited on (never killed by name).
Exit code 0 = every test passed."""
import html
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import threading
import time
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
    "tool4": "scenario=normal&speed=20",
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
    "own-slow": "scenario=normal&speed=20&own=slow",
    "own-known": "scenario=normal&speed=20&known=1",
    "nohc022": "scenario=normal&speed=20",
    "nohcoff022": "scenario=normal&speed=20",
    "firstuse": "scenario=normal&speed=20",
    "window023": "scenario=normal&speed=20",
    "falsefine": "scenario=normal&speed=20",
    "small024": "scenario=normal&speed=20",
    "small025": "scenario=normal&speed=20",
    "tools024": "scenario=normal&speed=20",
    "notice": "scenario=greyed&speed=20",
    "notice1024": "scenario=greyed&speed=20",
    "notice1400": "scenario=greyed&speed=20",
    "small": "scenario=normal&speed=20&set=resaver:C:\\Users\\you\\Tools\\ReSaver++",
    "laptop": "scenario=normal&speed=20&set=resaver:C:\\Users\\you\\Tools\\ReSaver++",
}
# milliseconds of page time a suite may take (the others: 30000)
BUDGET = {"tool3": 90000, "clicks": 900000, "small": 900000, "laptop": 900000}
# the window of a suite (the others: 1400,1000): a page of 900x560 (the smallest window) and of 1280x650 (a 1080p
# screen at 150 percent); a headless window has 22 and 98 more
SIZE = {"small": "922,658", "laptop": "1302,744", "real022": "1302,1000", "notice": "922,866", "notice1024": "1046,866"}


def run(suite, prof):
    url = PAGE + "?" + urllib.parse.quote(SUITES[suite] + "&test=" + suite, safe="=&:\\") + "#home"
    # the page is written out when its tests are over; the browser can need minutes more to close on a busy PC, or never close.
    # The answer is the page's: once it is there in full the browser has 20 s, then it is ended
    dom, began, done = bytearray(), time.time(), None
    p = subprocess.Popen([EDGE, "--headless=new", "--disable-gpu", f"--user-data-dir={os.path.join(prof, suite)}", "--allow-file-access-from-files",
                          "--window-size=" + SIZE.get(suite, "1400,1000"), f"--virtual-time-budget={BUDGET.get(suite, 30000)}", "--dump-dom", url],
                         stdout=subprocess.PIPE, stderr=subprocess.DEVNULL)
    reader = threading.Thread(target=lambda: [dom.extend(x) for x in iter(lambda: p.stdout.read1(65536), b"")], daemon=True)
    reader.start()
    while p.poll() is None and time.time() - began < 600 and (done is None or time.time() - done < 20):
        time.sleep(.2)
        if done is None and b"</html>" in dom[-200:]:
            done = time.time()
    if p.poll() is None:
        subprocess.run(["taskkill", "/T", "/F", "/PID", str(p.pid)], capture_output=True)
        p.wait()
    reader.join(10)
    m = re.search(r'<pre id="test-results">(.*?)</pre>', dom.decode("utf-8", "replace"), re.S)
    if not m:
        return {"suite": suite, "pass": 0, "fail": 1, "results": [{"test": "page", "ok": False, "what": f"no results (the page did not finish in {time.time() - began:.0f} s)"}]}
    return json.loads(html.unescape(m.group(1)))


def main():
    names = sys.argv[1:] or list(SUITES)
    prof = tempfile.mkdtemp(prefix="edgea_")
    try:
        return suites(names, prof)
    finally:
        clean(prof)


def clean(prof):
    """The browser's throwaway profile goes again: 10 MB and 200 files a run. The browser lets go of its files a moment after its end."""
    for _ in range(60):
        shutil.rmtree(prof, ignore_errors=True)
        if not os.path.exists(prof):
            return
        time.sleep(0.25)
    print(f"note: {prof} could not be deleted")


def suites(names, prof):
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
