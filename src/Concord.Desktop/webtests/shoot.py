"""Screenshots of web A's pages (Home, the five cards and their states, the cleaned-copy dialog, Running) with the fake
adapter, from web/index.html on disk in headless Edge. usage: python -I shoot.py OUTDIR [name-filter] (a shot already in OUTDIR is kept; delete it to take it again)
Each shot: name, query (scenario / set / speed / do steps of harness.js), route, height. Edge runs with a throwaway
profile folder; only the process this script started is waited on (never killed by name)."""
import atexit
import os
import shutil
import subprocess
import sys
import tempfile
import urllib.parse

EDGE = r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"
HERE = os.path.dirname(os.path.abspath(__file__))
PAGE = "file:///" + os.path.join(HERE, "..", "web", "index.html").replace("\\", "/")
RS = "set=resaver:C:\\Users\\you\\Tools\\ReSaver++"
SHOTS = [
    ("01_home", "scenario=normal&speed=0", "home", 1250),
    ("01b_home_commands_shown", "scenario=normal&speed=0&set=show_commands:1", "home", 1300),
    ("02_home_empty", "scenario=empty&speed=0", "home", 1000),
    ("03_home_error", "scenario=error&speed=0", "home", 1000),
    ("04_home_greyed", "scenario=greyed&speed=0", "home", 1150),
    ("10_crashes", "scenario=normal&speed=0&do=stopall", "card/crashes", 2300),
    ("10b_crashes_verdict_confirm", "scenario=normal&speed=0&do=stopall;click:[data-crash=\"1\"] [data-v=\"fixed\"]", "card/crashes", 1000),
    ("10c_crashes_empty", "scenario=empty&speed=0", "card/crashes", 900),
    ("10d_crashes_error", "scenario=error&speed=0", "card/crashes", 900),
    ("10e_crashes_greyed", "scenario=greyed&speed=0", "card/crashes", 900),
    ("11_dlls", "scenario=normal&speed=0&do=stopall", "card/dlls", 1150),
    ("11b_dlls_empty", "scenario=empty&speed=0", "card/dlls", 900),
    ("11c_dlls_error", "scenario=error&speed=0", "card/dlls", 900),
    ("11d_dlls_greyed", "scenario=greyed&speed=0", "card/dlls", 900),
    ("12_saves", "scenario=normal&speed=0&do=stopall", "card/saves", 1050),
    ("12b_saves_clean_dialog", "scenario=normal&speed=0&" + RS + "&do=stopall;click:[data-action=\"clean\"]", "card/saves", 1050),
    ("12c_saves_clean_done", "scenario=normal&speed=20&" + RS + "&do=stopall;click:[data-action=\"clean\"];click:[data-action=\"clean-go\"];wait:1500", "card/saves", 1050),
    ("12d_saves_empty", "scenario=empty&speed=0", "card/saves", 900),
    ("12e_saves_error", "scenario=error&speed=0", "card/saves", 900),
    ("12f_saves_greyed_no_resaver", "scenario=greyed&speed=0", "card/saves", 1050),
    ("13_plugins", "scenario=normal&speed=0&do=stopall", "card/plugins", 1350),
    ("13b_plugins_loot", "scenario=normal&speed=0&do=stopall", "card/plugins/loot", 1000),
    ("13c_plugins_masters", "scenario=normal&speed=0&do=stopall", "card/plugins/masters", 1000),
    ("13d_plugins_greyed", "scenario=greyed&speed=0", "card/plugins", 1000),
    ("13e_plugins_empty", "scenario=empty&speed=0", "card/plugins", 900),
    ("13f_plugins_error", "scenario=error&speed=0", "card/plugins", 900),
    ("14_updates", "scenario=normal&speed=0&do=stopall", "card/updates", 1200),
    ("14b_updates_ask_nexus", "scenario=normal&speed=0&do=stopall;click:[data-action=\"check\"][data-card=\"updates\"]", "card/updates", 1000),
    ("14c_updates_greyed", "scenario=greyed&speed=0", "card/updates", 1000),
    ("14d_updates_empty", "scenario=empty&speed=0", "card/updates", 1000),
    ("14e_updates_error", "scenario=error&speed=0", "card/updates", 900),
    ("20_running", "scenario=normal&speed=0&do=click:details summary", "jobs", 1250),
    ("20b_running_stopped", "scenario=normal&speed=0&do=stopall", "jobs", 1000),
    ("20c_running_error_scenario", "scenario=error&speed=0", "jobs", 1000),
    # guifixweb1221: the screens the real-list test findings changed
    ("fx01_home_long_save_nexus_never", "scenario=normal&speed=0&do=stopall;fx:longsave;fx:nexusnever;fx:manyplugins;fx:fixesin", "home", 1300),
    ("fx02_saves_long_name_no_placeholders", "scenario=normal&speed=0&do=stopall;fx:longsave;click:[data-part=\"save-tech\"] summary", "card/saves", 1000),
    ("fx03_plugins_paged", "scenario=normal&speed=0&do=stopall;fx:manyplugins", "card/plugins", 1500),
    ("fx04_plugins_one_kind_open_row", "scenario=normal&speed=0&do=stopall;fx:manyplugins;route:card/plugins/hc/dangling/1;click:details.item summary", "card/plugins", 1300),
    ("fx05_plugins_generator_row", "scenario=normal&speed=0&do=stopall;fx:manyplugins;click:[data-plugin=\"PG_1.esp\"] summary", "card/plugins", 1100),
    ("fx06_dlls_all_fine", "scenario=normal&speed=0&do=stopall;fx:dllsfine;click:[data-part=\"dll-notes\"] summary", "card/dlls", 1000),
    ("fx07_crashes_fixes_installed", "scenario=normal&speed=0&do=stopall;fx:fixesin", "card/crashes", 1400),
    ("fx08_running_stopping", "scenario=normal&speed=0&do=stopall;fx:stopping;route:jobs;click:[data-action=\"stop\"]", "jobs", 900),
    ("fx09_loading_page", "scenario=normal&speed=0&do=stopall;fx:slowpage", "home", 700),
]


def main():
    out_dir = sys.argv[1]
    flt = sys.argv[2] if len(sys.argv) > 2 else ""
    os.makedirs(out_dir, exist_ok=True)
    prof = tempfile.mkdtemp(prefix="edgea_")
    atexit.register(shutil.rmtree, prof, ignore_errors=True)
    for name, query, route, h in SHOTS:
        if flt and flt not in name:
            continue
        q = query if "do=" in query else query + "&do=wait:50"
        url = PAGE + "?" + urllib.parse.quote(q, safe="=&:;\\") + "#" + route
        out = os.path.join(out_dir, name + ".png")
        if os.path.exists(out):
            continue
        p = subprocess.Popen([EDGE, "--headless=new", "--disable-gpu", "--hide-scrollbars", f"--user-data-dir={prof}",
                              "--allow-file-access-from-files", f"--window-size=1400,{h}", "--virtual-time-budget=6000",
                              f"--screenshot={out}", url], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        try:
            p.wait(timeout=120)
        except subprocess.TimeoutExpired:
            subprocess.run(["taskkill", "/T", "/F", "/PID", str(p.pid)], capture_output=True)
            print("timed out:", name)
            continue
        print(name, "ok" if os.path.exists(out) else "MISSING", flush=True)


if __name__ == "__main__":
    main()
