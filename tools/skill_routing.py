"""Puts the one "Which tool for what" block into every Concord SKILL.md (plugin\\skills\\*, plugin\\part1\\skills\\*, and
any skill folder given), so the routing never drifts between copies. Run after editing the table here:

    python -I tools/skill_routing.py [--check] [EXTRA_SKILLS_DIR ...]

The block sits between the begin / end markers; a skill without them gets it after its first heading. The Part 1 copy
leaves out commands only the full build has. --check exits 1 when a file is not up to date (writes nothing).
"""
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
BEGIN = "<!-- tools-routing:begin (made by tools/skill_routing.py - edit the table there, not here) -->"
END = "<!-- tools-routing:end -->"

ROWS_FULL = [
    ("Change a record, make or patch a plugin, place an asset, Papyrus compile, BSA, NIF, Nexus lookups", "houseCARL"),
    ("An MO2 write (mods / plugins on, off, moved)",
     "mo2-agent or houseCARL, inside Concord's window: `concord_release action=\"mo2 begin\"` (lock + backup), the write, "
     "`\"mo2 check\"`, `\"mo2 end\"` (ledger + lock back); `\"mo2 rollback\"` with MO2 closed"),
    ("A hand edit inside another author's mod (an update undoes it)", "`concord_update action=\"redo add\"`; after an update `\"redo check\"`"),
    ("Any save question: will it load, long strings, script bloat, suspended stacks, unattached / undefined instances, floods",
     "ReSaver++ on a COPY, through `concord_logs action=\"saves report\"` (its report and Concord's own checks in one answer); "
     "a cleaned copy: `action=\"saves clean\"` after the user's yes - the original is never touched"),
    ("The running game: console, Papyrus calls, live refs, scenario scripts",
     "DevBench - skill devbench-in-game-testing (`concord_ship action=\"test export\"` writes its scenarios)"),
    ("In-game screenshots; motion recordings (OBS Studio through obs-websocket)", "skill devbench-screenshots"),
    ("Launching, readiness and closing the game around a test", "skill skyrim-autopilot"),
    ("Fixed-view benchmarks: frame time, a mod or setting A/B", "skill skyrim-benchmarking"),
    ("Play or test in Performance mode (a CPU with fast and slow cores)",
     "`concord_ship action=\"perf next game\"` after the user's yes, then launch the game the usual way; `\"perf off\"` ends it"),
    ("Live call stacks of a hang; a live save check (stack_report, check_save)", "SkyLink"),
    ("Saved Nexus pages: which are kept on this PC, a page's files and history, a search over them",
     "`concord_steward action=catalog` (args [status] | [search, NAME] | [page, ID] | [history, ID]; only add / refresh ask Nexus)"),
    ("How a mod was installed: which archive went into which folder, its version, the FOMOD choices",
     "`concord_steward action=installs` (args [show] | [show, MOD] | [gaps] | [choices, MOD]; recorded by Concord Capture in MO2)"),
    ("Offline analysis of the list and its logs, what changed and when (ledger), decisions and their memory", "Concord"),
]

ROWS_PART1 = [
    ("Change a record, make or patch a plugin, place an asset, Papyrus compile, BSA, NIF, Nexus lookups", "houseCARL"),
    ("An MO2 write (mods / plugins on, off, moved)",
     "mo2-agent or houseCARL, inside Concord's window: `concord_release action=\"mo2 begin\"` (lock + backup), the write, "
     "`\"mo2 check\"`, `\"mo2 end\"` (ledger + lock back); `\"mo2 rollback\"` with MO2 closed"),
    ("A hand edit inside another author's mod (an update undoes it)", "`concord_update action=\"redo add\"`; after an update `\"redo check\"`"),
    ("Any save question: will it load, script bloat, suspended stacks, unattached / undefined instances, floods",
     "ReSaver++ on a COPY, through `concord_logs action=\"saves report\"` (its report and Concord's own checks in one answer); "
     "a cleaned copy: `action=\"saves clean\"` after the user's yes - the original is never touched"),
    ("The running game: console, Papyrus calls, live refs, scenario scripts", "DevBench - skill devbench-in-game-testing"),
    ("In-game screenshots; motion recordings (OBS Studio through obs-websocket)", "skill devbench-screenshots"),
    ("Launching, readiness and closing the game around a test", "skill skyrim-autopilot"),
    ("Fixed-view benchmarks: frame time, a mod or setting A/B", "skill skyrim-benchmarking"),
    ("Live call stacks of a hang; a live save check (stack_report, check_save)", "SkyLink"),
    ("Offline analysis of the list and its logs", "Concord"),
]

TAIL = ("The DevBench Companion skills (devbench-*, skyrim-*) may carry a \"Local overrides for this machine\" section: it "
        "wins over the rest of that skill - read it first. Concord reads, reports and stages; a fix goes through the tool "
        "in this table.")


def block(rows):
    lines = [BEGIN, "## Which tool for what", "", "| The job | Tool |", "|---|---|"]
    lines += [f"| {a} | {b} |" for a, b in rows]
    lines += ["", TAIL, END]
    return "\n".join(lines)


OLD_TABLE = re.compile(r"## Which tool for what\n\n\| The job \| Tool \|\n\|---\|---\|\n(?:\|.*\|\n)+(?:\n(?:Concord reads and reports;[^\n]*\n(?:[^\n#][^\n]*\n)*))?")


def apply(text, rows):
    new = block(rows)
    if BEGIN in text and END in text:
        return re.sub(re.escape(BEGIN) + r".*?" + re.escape(END), lambda _: new, text, count=1, flags=re.S)
    if OLD_TABLE.search(text):
        return OLD_TABLE.sub(lambda _: new + "\n", text, count=1)
    # after the first heading's paragraph: the first "## " section starts after it
    m = re.search(r"^## ", text, flags=re.M)
    if m:
        return text[:m.start()] + new + "\n\n" + text[m.start():]
    return text.rstrip("\n") + "\n\n" + new + "\n"


def files(extra):
    out = []
    for base, rows in ((os.path.join(ROOT, "plugin", "skills"), ROWS_FULL), (os.path.join(ROOT, "plugin", "part1", "skills"), ROWS_PART1)):
        for d in sorted(os.listdir(base)):
            f = os.path.join(base, d, "SKILL.md")
            if os.path.isfile(f):
                out.append((f, rows))
    for base in extra:
        part1 = "part1" in base.replace("\\", "/").split("/")
        for d in sorted(os.listdir(base)):
            f = os.path.join(base, d, "SKILL.md")
            if os.path.isfile(f):
                out.append((f, ROWS_PART1 if part1 else ROWS_FULL))
    return out


def main(argv):
    check = "--check" in argv
    extra = [a for a in argv if not a.startswith("--")]
    stale = 0
    for f, rows in files(extra):
        with open(f, encoding="utf-8", newline="") as fh:
            text = fh.read()
        crlf = "\r\n" in text
        new = apply(text.replace("\r\n", "\n"), rows)
        if crlf:
            new = new.replace("\n", "\r\n")
        if new != text:
            stale += 1
            print(("stale: " if check else "updated: ") + os.path.relpath(f, ROOT))
            if not check:
                tmp = f + f".{os.getpid()}.tmp"
                with open(tmp, "w", encoding="utf-8", newline="") as fh:
                    fh.write(new)
                os.replace(tmp, f)
    print(f"{stale} file(s) {'stale' if check else 'updated'}")
    return 1 if check and stale else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
